# Kịch bản demo WF-04: Phân bổ bao tiêu, bán sỉ, giao hàng và quyết toán

Bản chép ngày 21/12/2026 từ Claude Docs: https://claude.ai/artifact/Xb6z4aR3rKPBSdP9uvGY3w

WF-04 bắt đầu khi kiểm phẩm đã chốt kết quả đầu ra và Lô có cua đạt chuẩn. Kịch bản đi theo thứ tự: phân bổ cho đơn bao tiêu, bán sỉ phần còn lại, giữ cua chờ giao, giao hàng, xử lý hàng tồn, rồi quyết toán và đóng Lô. Đo và phân hạng thuộc WF-03, để ở cuối trang làm phần chuẩn bị.

Mỗi bước chỉ ghi việc cần làm và kết quả đúng. Lý do nghiệp vụ, mã lỗi và dẫn chứng của các trường hợp ngoài luồng nằm ở tab **Unhappy case & dẫn chứng**, đánh số UC-01, UC-02…

> **Ghi chú quan trọng trước khi demo (21/12/2026)**
>
> - Lô chính phải phân hạng xong ở WF-03 trước khi mở WF-04.
> - Kịch bản bám nhánh `develop` (đã gồm PR #376). Chạy DbMigrator để áp tới V096 trước buổi demo.
> - Lô chính chỉ đi tới lúc **quyết toán bị chặn** (UC-14); bước 6 chạy trên Lô đã đủ 6 điều kiện.
> - Khách sỉ tự đặt cua trên web và trả cọc 20%. Phần này nằm ở nhánh `feat/wholesale-surplus-orders`, chưa gộp vào `develop`; demo bước 2 phải chạy nhánh này.
> - Hạng chỉ còn **Đạt / Chưa đạt**; size hiện theo khoảng gram.

*Màu vai trò ở đầu mỗi bước:* **Người nuôi** · **Kiểm phẩm** · **Khách sỉ** · **Quản trị** · **Nhà đầu tư** · **Kết quả đúng**.

## Đầu vào và lưu ý thời gian

| Cần có | Số liệu mẫu | Lấy từ |
|---|---|---|
| Lô P đã phân hạng xong (gọi là Lô chính) | Nuôi 32 con: 2 con chết, 2 con bị loại, còn 28 con đạt chuẩn | WF-03 |
| Đơn bao tiêu đã đặt cọc của nhà đầu tư | 10 con, cọc 400.000 đ (20% của 2.000.000 đ) | WF-02 |
| Vốn của Lô đã xác nhận | 4.000.000 đ; người bao tiêu góp 1.250.000 đ | WF-02 |
| Hai mốc giải ngân đã chi xong | 3.600.000 đ và 400.000 đ | WF-02, WF-03 |

Ghi lại mã Lô chính, mã đơn bao tiêu và mã đợt giao trước khi bắt đầu.

Lô chỉ tính quyết toán được khi đủ 6 điều kiện. Điều kiện 5 cần mọi hạn đổi trả đã qua, và không có lối tắt dev cho hạn này. Vì vậy trong một buổi demo, Lô chính đi tới bước bị chặn quyết toán và đối soát xong; **bước 6 chạy trên một Lô đã chuẩn bị sẵn đủ 6 điều kiện**. Nói rõ điều này với hội đồng (UC-14).

## Bước 1. Phân bổ cua cho đơn bao tiêu

Kết quả của bước: 10 con được giữ cho đơn bao tiêu, 18 con còn lại chưa có người mua.

1. **Người nuôi:** vào `/operator/batches`, mở Lô chính. Lô đang ở trạng thái Đang bán vì mọi con đều có kết quả phân hạng.
2. **Người nuôi:** mở tab **Đặt trước và giao hàng**, bấm mở mục **Phân bổ cua**. Đối chiếu mã cua, đơn và quy cách.
3. **Kết quả đúng:** hệ thống đã tự giữ cua cho đơn bao tiêu ngay khi kiểm phẩm duyệt hạng. Mỗi mã cua chỉ thuộc một đơn. Con chết, bị loại hoặc Chưa đạt không được giữ cho đơn. (UC-08)
4. Nói thêm trường hợp thiếu hàng: chỉ có 8 con đạt cho đơn 10 con thì người bao tiêu chọn nhận 8 con hoặc huỷ đợt; cách nào thì cọc của 2 con thiếu (80.000 đ) cũng không bị mất. (UC-19)

**Ghi lại:** mã 10 con đã giữ cho đơn bao tiêu.

## Bước 2. Bán phần còn lại cho khách sỉ

Kết quả của bước: nhà hàng tự đặt hết 18 con trên web theo giá đã chốt và trả cọc 20%.

1. **Người nuôi:** mở tab **Bán có hoá đơn** của Lô. Ô **Cua còn bán được** là 18 con, kèm ghi chú cua đang bán trên trang mua sỉ. Người nuôi không gõ tên khách và giá để bán phần dư. (UC-20)
2. **Khách sỉ:** đăng nhập cổng khách hàng, vào `/customer/direct-sales`, xem khung **Cua sỉ theo Lô**. Mỗi Lô là một thẻ riêng, ghi rõ mã Lô, số con còn lại và từng loại cua theo khoảng cân (ví dụ "Cua gạch 300–<350 g"), không có chữ size M/L/XL. Lô còn 18 con, 625.000 đ/kg, đúng giá đã chốt khi tạo Lô. Có nhiều Lô thì khách chọn số con ở Lô nào bấm tiếp ở Lô đó.
3. **Khách sỉ:** thử nhập 15 con. Hệ thống chặn vì sẽ để lại 3 con lẻ không bán được. (UC-23)
4. **Khách sỉ:** bấm **Mua hết 18 con**, thấy "Đã chọn 18 con, tạm tính 3.600.000 đ", rồi bấm **Tiếp tục: chọn nơi nhận, giờ nhận và đặt cọc**. Trang chốt đơn của riêng Lô này mở ra, số con đã chọn nằm trong đường dẫn nên tải lại vẫn giữ. Ở đây khách mới chọn địa chỉ và giờ nhận, nên không bị lẫn thông tin giữa các Lô.
5. **Khách sỉ:** chọn địa chỉ nhận, ngày nhận, giờ và phút (phút chọn theo bước 10: 00, 10 … 50). Giờ nhận sớm nhất là lúc đặt cộng 2 giờ giữ cọc cộng 3 giờ báo trước, tức khoảng 5 giờ sau; các giờ và phút trước mốc này bị khoá, không chọn được. Bấm **Đặt mua**. Cọc 20% là 720.000 đ.
6. **Khách sỉ:** chuyển cọc bằng mã VietQR trên trang đơn. Demo thì dùng **Giả lập đã chuyển khoản**. Cua được giữ 2 giờ; quá hạn chưa cọc thì đơn tự huỷ và cua bán lại.
7. **Kết quả đúng:** sau khi cọc, đơn ở trạng thái **Chờ người nuôi xác nhận** (BR-N14). Người nuôi xác nhận thì đơn chuyển sang **Đã xác nhận**, trang mua sỉ hết cua của Lô này. Người nuôi thấy đợt giao 18 con của nhà hàng ở tab **Đặt trước và giao hàng**.

**Luật khi khách mua sỉ** (nói với hội đồng nếu bị hỏi):

- Số con tối thiểu mỗi đơn, tỷ lệ cọc và thời gian giữ cua chờ cọc đều do admin cấu hình trong trang tham số, không cố định trong code. Mặc định: 10 con, cọc 20%, giữ 120 phút.
- Mỗi khách chỉ có một đơn chờ cọc ở mỗi Lô. Muốn đặt lại thì chuyển cọc hoặc huỷ đơn đang chờ.
- Người nuôi của Lô và bên liên quan không được mua cua của Lô mình.
- Mỗi loại cua chỉ chọn một dòng trong đơn. Chọn quá số con còn lại, hoặc loại cua vừa hết trong lúc khách đang xem, thì hệ thống báo rõ và khách tải lại trang.
- Giờ nhận phải sau mốc sớm nhất (lúc đặt, cộng giữ cọc, cộng 3 giờ báo trước). Mốc 3 giờ có trong code nhưng BR 19/12 chưa ghi, chờ nhóm chốt. Giờ sớm hơn mốc bị từ chối, cả khi gọi trực tiếp API. Bước phút 10 chỉ áp ở giao diện, API chưa ép.
- Cua bị trả về trại (đã về, còn sống) tự lên lại trang mua sỉ.
- Người nuôi chỉ bán phần dư có hoá đơn khi thanh lý, khi biểu quyết bán phần dư đã thông qua, hoặc khi người bao tiêu cam kết từ chối nhận.
- Đợt giảm giá 20% trong 7 ngày sau biểu quyết (BR-N19 đến BR-N22, BR-N31) chưa có trong code, không demo. Trong đợt: mua từ 20 con, trả đủ 100% trước, nhà đầu tư của Lô không được mua.

Nếu Lô có cua Chưa đạt, cua này cũng lên trang mua sỉ và ghi rõ **Loại 2**. Hệ thống tính sẵn giá: giá cua Đạt cùng khoảng cân trừ mức giảm của Lô.

**Ghi lại:** mã đơn mua sỉ, số tiền tạm tính và số tiền cọc.

## Bước 3. Giữ cua chờ giao

Kết quả của bước: hội đồng thấy cua đã có đơn vẫn phải được chăm sóc tới lúc xuất, và biết ai trả chi phí từng giai đoạn.

| Khoảng thời gian | Ai trả thức ăn và điện nước |
|---|---|
| Trong chu kỳ nuôi | Ngân sách vận hành đã duyệt |
| Ngày bán 1–7 | Vốn góp, đã tính trong chi phí chuẩn |
| Ngày bán 8–14 | Người nuôi tự chịu |
| Sau ngày bán 14 | Chỉ gia hạn khi đã thống nhất thời gian, mức chi và nguồn trả |

1. **Người nuôi:** trả từng con về đúng hộp cũ sau khi phân hạng và chăm sóc tới lúc đóng gói. Phần này nói bằng lời, hệ thống chưa quản lý hộp ở giai đoạn bán.
2. Con đang giữ cho đơn mà chết trước khi xuất: hệ thống gỡ con đó khỏi đơn và bù con khác cùng quy cách nếu còn. (UC-22)

## Bước 4. Giao đơn bao tiêu, đơn mua sỉ và nghiệm thu

Kết quả của bước: người bao tiêu nhận hàng, cọc được trừ vào tiền hàng, hoá đơn chỉ tính phần nhận, và còn 1 con bị từ chối chờ đối soát.

1. **Người nuôi:** trong tab **Đặt trước và giao hàng**, bấm **Lập chuyến** cho đợt giao của đơn bao tiêu. Phải lập trước giờ nhận ít nhất 3 giờ.
2. **Người nuôi:** vào `/operator/deliveries`, mở chuyến, nhập **Cân xuất giao** (kg, tối đa 3 chữ số thập phân) rồi bấm **Xuất hàng**.
3. Khi nhận hàng, bấm **Nhận hàng, cân lần hai**, ghi số cân và tình trạng cua. (UC-09)
4. Bấm **Báo vấn đề khi nhận**, ghi **1 con bị từ chối** (mã cua và lý do), rồi **Lập biên bản nghiệm thu**.
5. **Nhà đầu tư:** vào `/investor/offtake/orders/<mã đơn>`, xem biên bản và xác nhận nghiệm thu. **Nếu không xác nhận trong 12 giờ, hệ thống tự xác nhận.** (UC-10)
6. **Kết quả đúng:**
   1. **Cọc đã trừ** vào phần đã nghiệm thu; phần còn lại hiện ở **Còn phải trả**. Ví dụ nhận đủ 10 con trị giá 2.065.000 đ thì trả thêm 2.065.000 − 400.000 = 1.665.000 đ.
   2. Hoá đơn chỉ tính phần đã nhận.
   3. Chuyến hiện khung **Đối soát 1 con nhà hàng trả hoặc giao thiếu**. Chưa đối soát vội: để con này treo cho bước ngoại lệ. (UC-11)
7. **Nhà đầu tư:** trả phần còn lại bằng **Giả lập đã chuyển khoản**. Đây là tiền mới, không trừ vào vốn đã góp. (UC-12)

**Khách sỉ:** đơn mua sỉ 18 con đi đúng các mục 1, 2, 3 và 5 ở trên. Khách ghi số cân và xác nhận nghiệm thu ở trang đơn của mình trong cổng khách hàng. Ví dụ nhận 5,7 kg thì tiền hàng 3.562.500 đ, trừ cọc 720.000 đ, còn trả 2.842.500 đ trong 24 giờ.

**Ghi lại:** cân xuất, cân nhận, biên bản nghiệm thu, hoá đơn, khoản thu.

## Ngoại lệ đã khai báo: quyết toán bị chặn khi còn cua chưa đối soát

Kết quả của bước: hệ thống chặn tính quyết toán với mã `settlement.batch_not_ready`, và điều kiện 1 đạt lại sau khi người nuôi đối soát con cua. (UC-14)

1. **Quản trị**: vào `/admin/settlements`, mở Lô chính, bấm **Tính bảng nháp**.
2. **Kết quả đúng**: bị chặn với `settlement.batch_not_ready`. Khung **Điều kiện quyết toán** cho thấy điều kiện 1 ("Mọi con cua đã nhận đã được giao, bán, ghi chết hoặc huỷ") chưa đạt.
3. **Người nuôi**: mở lại chuyến ở `/operator/deliveries`, trong khung đối soát chọn một trong hai, rồi bấm **Lưu đối soát**:
   1. **Đã về trại, còn sống**: cua quay lại tồn đã phân hạng và tự lên lại trang mua sỉ.
   2. **Chết hoặc mất khi vận chuyển**: bắt buộc ghi chuyện gì đã xảy ra; cua tính vào hao hụt.
4. **Kết quả đúng**: con cua hết treo; điều kiện 1 đạt khi mọi con đã đóng. Hai điều kiện về hạn đổi trả và khiếu nại vẫn chờ thời gian thật, nên chưa tính lại ngay trong buổi demo.

## Bước 5. Khiếu nại, hàng tồn và biểu quyết

Kết quả của bước: khiếu nại được trừ vào phần còn nợ, và con cua trả về được bán lại hoặc có quyết định của nhà đầu tư.

1. **Khiếu nại** (sau khi nghiệm thu, trong hạn đổi trả): (UC-13)
   1. **Nhà đầu tư:** mở tab **Khiếu nại, đánh giá** của đơn bao tiêu và khiếu nại vài con.
   2. **Người nuôi:** phản hồi khiếu nại trong hạn.
   3. **Quản trị:** vào `/admin/claims` và **Chấp nhận** khiếu nại đã chuyển lên.
   4. **Kết quả đúng:** tiền bù trừ vào phần còn nợ; nếu không còn nợ thì hoàn tiền.
2. **Không trả tiếp:** nếu người bao tiêu không trả phần còn lại tới **Hạn trả**, **đơn mất cọc và phần còn lại thành nợ**. (UC-12)
3. **Người nuôi:** kiểm kê cua chưa có đơn ở tab **Bán có hoá đơn**. Nếu bước ngoại lệ chọn **Đã về trại, còn sống** thì có 1 con. Con này đang bán trên trang mua sỉ theo giá đã chốt; khách phải mua hết phần còn lại.
4. **Người nuôi:** muốn bán với giá khác giá đã chốt thì vào tab **Giải ngân và quyết toán**, bấm **Mở biểu quyết**, chọn **Bán phần dư** và ghi nội dung đề xuất. Thời hạn mặc định 72 giờ.
5. **Nhà đầu tư:** vào `/investor/decisions`, chọn **Đồng ý** hoặc **Không đồng ý**. Phiếu tính theo vốn đã góp; tiền cọc bao tiêu không tính vào phiếu. (UC-21)
6. **Kết quả đúng:** bên có trên 50% tổng vốn có quyền thì có kết quả ngay. Thông qua rồi thì người nuôi tự lập được đơn có hoá đơn cho con cua tồn; Lô vẫn mở tới khi xử lý xong.

## Bước 6. Quyết toán, chi tiền và đóng Lô

Kết quả của bước: bảng quyết toán được công bố, trả lời góp ý, duyệt, chi đủ mọi lệnh, và Lô chuyển sang Đã đóng. Chạy trên Lô đã đủ 6 điều kiện.

1. **Quản trị**: vào `/admin/settlements`, mở Lô, kiểm tra khung **Điều kiện quyết toán** đủ 6/6, bấm **Tính bảng nháp**. Kiểm tra:
   1. doanh thu thực thu;
   2. phí nền tảng;
   3. chi phí chuẩn đã khoá;
   4. thù lao người nuôi;
   5. phần chia của từng nhà đầu tư theo tỷ lệ vốn.
2. **Quản trị**: bấm **Công bố, lấy góp ý** (hạn góp ý tối thiểu 7 ngày).
3. **Nhà đầu tư**: vào `/investor/settlements`, xem phần của mình và gửi góp ý.
4. **Người nuôi**: vào `/operator/settlement` để xem thù lao.
5. **Quản trị**: bấm **Trả lời góp ý**. **Còn góp ý chưa trả lời thì không duyệt được.** (UC-15)
6. **Quản trị**: bấm **Kết thúc hạn góp ý (dev)** ngay trên trang bảng quyết toán (không cần Swagger), rồi bấm **Duyệt**. **Thử duyệt trước khi kết thúc hạn thì bị chặn.** (UC-15, UC-16)
7. **Quản trị**: vào `/admin/finance`, tab lệnh chi, **Gửi** từng lệnh: phí nền tảng, tiền người nuôi, tiền từng nhà đầu tư. (UC-17)
8. **Kết quả đúng**: mọi lệnh chi thành công, thông báo "Đã chi xong mọi lệnh. Lô đã đóng.", Lô chuyển sang **Đã đóng**.

**Ghi lại:** bảng quyết toán, lệnh chi và trạng thái từng lệnh.

## Dữ liệu trên máy dev (16/12/2026)

DB `CrabShareDev` chưa có Lô P nào đủ 28 con đạt chuẩn và đơn bao tiêu 10 con như số liệu mẫu. Có thể dùng tạm ba Lô sau:

| Lô | Loại | Trạng thái | Cua | Dùng cho |
|---|---|---|---|---|
| `CS-2612-PH1` | P | Đang thu hoạch | 6 con đang lưu nuôi | Phần chuẩn bị WF-03 (chưa có đơn) |
| `CS-2612-GH1` | T | Đang bán | 20 đã phân bổ, 20 đã giao | Bước 4 và ngoại lệ (4 đơn, mỗi đơn 1 đợt) |
| `CS-2612-QT1` | P | Chờ quyết toán | 10 con đã bán | Bước 6 (1 đơn 4.500.000 đ đã hoàn tất) |

Muốn đúng số liệu mẫu (28 con đạt chuẩn, 10 con bao tiêu, 18 con bán sỉ) thì cần chạy WF-01 đến WF-03 để tạo Lô chính mới.

## Chuẩn bị dữ liệu cho khách mua sỉ

Trang mua sỉ chỉ hiện Lô đủ các điều kiện sau. Thiếu một điều kiện thì khách không thấy Lô nào ("sao tôi không thấy lô nào đang bán").

1. Lô đã phân hạng xong, trạng thái **Đang bán**, còn cua Đạt hoặc loại 2 chưa có đơn.
2. Lô không có người bao tiêu cam kết mua phần còn lại. Lô đã có người bao tiêu cam kết thì cua không lên trang mua sỉ.
3. Từ 10 con trở lên. Lô dưới 20 con thì khách phải mua hết một lần.
4. DB đã chạy DbMigrator tới V096 (bảng đơn mua sỉ). Giá lấy từ chào giá của Lô, đã khoá lúc tạo Lô.
5. Có tài khoản khách hàng và ít nhất một địa chỉ nhận hàng trong khu vực giao.

Bộ Lô mẫu để thử nhiều Lô cùng lúc (tạo trên DB test, không phải `CrabShareDev`):

| Lô | Cua còn | Cách mua khi thử |
|---|---|---|
| `CS-2612-WF5` | 12 con (10 Đạt, 2 loại 2) | Phải mua hết 12 con vì dưới 20 con |
| `CS-2612-WF6` | 30 con (26 Đạt, 4 loại 2) | Mua từ 10 con, thử để lại dưới 10 con thì bị chặn |
| `CS-2612-WF7` | 15 con Đạt | Mua hết 15 con, thử 10 con thì bị chặn vì để lại 5 con lẻ |

Máy dev `CrabShareDev` hiện chưa có Lô nào đủ điều kiện: 3 Lô đang bán đều đã có người bao tiêu cam kết, và V096 chưa áp. Muốn demo trên máy dev thì chạy DbMigrator rồi tạo Lô theo bước 1 đến 3 ở trên.

## Chỗ cách chia việc mới khác với hệ thống (tới 21/12/2026)

Các điểm dưới đây ảnh hưởng tới buổi demo; nói trước với hội đồng nếu bị hỏi.

| Điểm | Hiện trạng | Ảnh hưởng khi demo |
|---|---|---|
| Bản khai báo WF-04 đã nộp | Tên cũ là “Grading, Customer Delivery, and Batch Settlement”, còn gồm phân hạng | Lệch với cách chia mới; cần sửa bản khai báo hoặc nói rõ phân hạng đã sang WF-03 |
| Khách sỉ tự đặt cua trên web | Đã làm ở nhánh `feat/wholesale-surplus-orders`, chưa gộp vào `develop`. Đơn đi qua cọc 20%, chuyến giao và nghiệm thu | Chạy đúng nhánh này và DbMigrator tới V096 thì mới demo được bước 2 |
| Trả cua về hộp cũ khi chờ bán | Hệ thống kết thúc liên kết hộp khi kiểm phẩm duyệt hạng | Bước 3 chỉ nói bằng lời, không có màn hình |
| Thiếu hàng cho nhiều người bao tiêu | Tài liệu chia việc đề xuất chia theo tỷ lệ số con đã đặt; hệ thống ưu tiên đợt giao tới hạn sớm, rồi đơn cọc trước | Demo với một đơn bao tiêu để không gặp chỗ lệch |
| Hết 14 ngày bán | Chưa tự mở biểu quyết; người nuôi phải tự mở | Bước 5 mở biểu quyết bằng tay |
| Biểu quyết thanh lý sớm ít người bỏ phiếu | Tài liệu chia việc ghi 10% vốn đồng ý, 90% im lặng thì thông qua khi hết hạn. BR 19/12 (BR-N16 đến BR-N18): biểu quyết 2 ngày; hết hạn không ai bỏ phiếu, hoặc hoà, thì chọn giảm giá. Không có gia hạn 24 giờ | Trả lời theo BR 19/12 (UC-21); cần kiểm tra màn hình biểu quyết còn theo luật 20/12 không |
| Business Rule v1.5 | Vẫn ghi ba mức Đặc cấp / Cấp 1 / Dưới ngưỡng (bảng 3.3, BR-043, BR-227). Đề xuất sửa đang chờ thầy duyệt: Đề xuất sửa BR v1.5 theo phương án A | Code đã theo đề xuất, lệch với BR bản hiện hành |
| Tên quy cách ở trang khách hàng và trang quản trị | Trang mua sỉ đã hiện khoảng cân. Trang đơn hàng của khách, trang QC của admin và chuẩn phân loại công khai vẫn còn chữ M, L, XL | Nhà hàng đặt mua sỉ thấy khoảng cân, nhưng vào trang đơn vẫn thấy “Size L” |
| Dữ liệu máy dev | DB phải chạy DbMigrator để áp tới V096 (V086 bỏ quy cách Đặc cấp, V094 thêm mức giảm giá cua dưới chuẩn, V096 thêm đơn mua sỉ) | Chưa áp thì chào giá và bộ quy tắc cũ vẫn còn Đặc cấp |
| Ba Lô mẫu CS-2612-* | Chưa kiểm tra lại sau V086 | Có thể còn chào giá quy cách đã Retired |
| Phép thử đèn soi độ chắc thịt | Chưa có nghiên cứu định lượng; hệ thống chỉ dùng chỉ số C và kiểm cảm quan | **Không nói đèn soi đo được độ chắc thịt** |
| Lô chính đúng số liệu mẫu | Chưa có Lô P đủ 28 con đạt chuẩn và đơn bao tiêu 10 con | Phải chạy WF-01 đến WF-03 trước, hoặc dùng ba Lô mẫu ở trên |
| Đợt giảm giá 20% sau biểu quyết (BR-N19 đến BR-N22) | Chưa có trong code mua sỉ; BR 19/12 có đầy đủ | Không demo; nói rõ nếu bị hỏi |
| Thời gian báo trước 3 giờ khi nhận hàng mua sỉ | Code dùng 3 giờ; BR 19/12 không có luật này | Chờ nhóm chốt |
| Người nuôi xác nhận đơn mua sỉ trước khi lập chuyến (BR-N14) | BR 19/12 có; chưa kiểm tra code có bước này không | Kiểm tra lại bước 2 mục 7 trước khi demo |
| Biểu quyết khi hết hạn bán (BR-182) | BR 19/12 có hai phương án: giảm 20% và bán thêm 7 ngày, hoặc dừng bán và chia cua. Màn hình hiện Đồng ý / Không đồng ý | Kiểm tra lại bước 5 trước khi demo |
| Ảnh chụp màn hình mới | Chưa chụp lại màn QC sau khi đổi hạng | Ảnh chụp trước 17/12 còn chữ Đặc cấp / Cấp 1 |

## Phần chuẩn bị thuộc WF-03: đo và phân hạng

Kết quả của bước: mọi con được đo có hạng do kiểm phẩm chốt, con đạt chuẩn được tự phân bổ vào đợt giao.

1. **Người nuôi:** vào `/operator/batches`, mở Lô chính, bấm **Bắt đầu thu hoạch** rồi xác nhận. (UC-01)
2. **Người nuôi**: mở tab **Thu hoạch và phân hạng**. Thẻ **Đo cua** đã chọn sẵn con kế tiếp chưa đo; bấm **Mở lượt đo ở trạm**.
   1. Đặt cua lên trạm GradeAI: trạm gửi khối lượng, ảnh, chiều dài mai; hệ thống đề xuất size và hạng.
   2. Không có trạm: mở **Tuỳ chọn thêm**, tích **Đo tay bằng cân và thước kẹp**, nhập khối lượng (30–**1.500 g, trên 1.000 g có cảnh báo**) và chiều dài mai (3–20 cm). Nói đây là phương án dự phòng.
   3. Con đang có lượt đo mở thì nút đổi thành **Tiếp tục lượt đo đang mở** hoặc **Chuyển lượt đo sang đo tay**. (UC-02)
3. Đo xong một con, thẻ chọn cua tự nhảy sang con kế tiếp. Lặp lại cho các con còn lại. Nhập thử một số cân sai (ví dụ 1.200 g cho mai 7,5 cm) để thấy cảnh báo. (UC-03, UC-04, UC-05)
4. **Kiểm phẩm**: vào `/qc`, mở Lô, làm đủ ba quyết định để hội đồng thấy:
   1. **Duyệt hạng** phần lớn số con. **Chỉ có hai hạng: Đạt (chắc thịt / có gạch) hoặc Chưa đạt**; size hiện bằng khoảng gram, ví dụ 300–&lt;350 g. Lô cua gạch phải chọn phán quyết gạch, chỉ Gạch nhiều mới được Đạt. (UC-18)
   2. **Giữ lại** một con; kiểm phẩm thứ hai xác nhận rồi duyệt hoặc loại. (UC-06)
   3. **Loại bỏ** một con, kèm lý do và ảnh. (UC-07)
5. **Kết quả đúng**: con được duyệt hạng tự phân bổ vào đợt giao đến hạn sớm nhất cùng quy cách, ưu tiên đơn có cọc. Con Chưa đạt hoặc ngoài khoảng cân (dưới chuẩn) không được phân bổ. (UC-08)

**Ghi lại:** mã các con đã duyệt hạng, quyết định của kiểm phẩm.

**Đã sửa 17/12/2026**: đo tay 30–1.500 g; hạng chỉ còn Đạt / Chưa đạt (Đặc cấp gộp vào Đạt); size hiện theo khoảng gram; cua gạch “Gạch ít” tính là không có gạch (PR #357).
