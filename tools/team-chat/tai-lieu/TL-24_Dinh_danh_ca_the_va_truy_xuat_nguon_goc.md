# TL-24_Dinh_danh_ca_the_va_truy_xuat_nguon_goc

TL-24
Định danh cá thể và truy xuất nguồn gốc
Mỗi con cua được nhận diện qua hộp nuôi đánh số; thu hoạch ghi nhận theo hộp và mỗi đơn giao có một mã QR truy về Lô và các hộp, không in tem từng con
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế nghiệp vụ (Design Decision Record)
Căn cứ pháp lý & học thuật | Phiếu đăng ký v1.4 (04/11/2026; mục 3.2 b: thu hoạch ghi nhận theo hộp, mỗi đơn giao có mã QR truy về Lô và các hộp; mục 3.2 c: khách quét mã QR của đơn); PHIEU V1.0.docx (Mục 3.2.b, Mục 3.2.d Traceability, Mục 3.2.e Supply-chain), Thông tư 17/2021/TT-BNNPTNT
Trạng thái | Đã chốt lại 04/11/2026 theo Phiếu v1.4 (BR-60 cần viết lại; làm căn cứ cho phần việc TP2 (thu hoạch theo hộp, truy xuất) và TP3 (đơn giao kèm mã QR)); phần truy xuất còn chờ Viên và Nhân xác nhận
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4 05/11/2026 – áp các quyết định chốt 05/11 (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Truy xuất nguồn gốc là một yêu cầu cốt lõi của đề tài. Phiếu v1.4 viết lại yêu cầu này: thu hoạch được ghi nhận theo hộp, và mỗi đơn giao có một mã QR truy về Lô và các hộp; khách hàng (người mua sỉ) quét mã QR của đơn để xem trại, Lô và hồ sơ thu hoạch. Đơn vị truy xuất vì vậy là đơn hàng cùng các hộp đã xuất cho đơn, không còn là từng con cua bán lẻ trên gian hàng (Storefront) như bản trước.
Tuy nhiên, việc triển khai định danh cá thể cho cua biển trong thực tế vấp phải một rào cản sinh học đặc thù mà các ngành chăn nuôi gia súc không gặp phải: Hiện tượng lột xác (Molting). Cua biển định kỳ rũ bỏ toàn bộ lớp vỏ kitin bên ngoài (bao gồm mai, vỏ càng, vỏ chân và lớp màng mắt) để lớn lên. Nếu áp dụng các phương pháp định danh vật lý truyền thống (như bấm thẻ nhựa vào mai, kẹp thẻ vào chân hoặc dán nhãn điện tử lên thân), 100% các vật mang định danh này sẽ bị rơi rụng theo lớp vỏ lột, làm đứt gãy hoàn toàn chuỗi dữ liệu truy vết.
Mặt khác, nếu áp dụng các giải pháp công nghệ cao như cấy vi chip dưới mô hoặc sử dụng vòng đeo chân điện tử RFID/NFC chống nước mặn: Chi phí phần cứng quá đắt đỏ (5.000 – 15.000 đồng/chip cộng với thiết bị đọc chuyên dụng hàng chục triệu đồng), chiếm tới 5–10% giá trị con cua, làm suy giảm nghiêm trọng biên lợi nhuận của nhà đầu tư và người nuôi; đồng thời người tiêu dùng phổ thông không thể tự quét kiểm tra bằng điện thoại thông thường.
Câu hỏi duy nhất tài liệu này phải trả lời: Làm thế nào để mỗi con cua được nhận diện suốt giai đoạn nuôi bất chấp hiện tượng lột xác, và mỗi đơn giao cho khách sỉ truy được về đúng Lô, đúng các hộp và hồ sơ thu hoạch của chúng, với chi phí vật tư và thao tác thấp nhất?
2. Ràng buộc chi phối lựa chọn (Căn cứ Phiếu v1.4, PHIEU V1.0 & Sinh học)
Ràng buộc căn cứ | Nội dung quy định | Hệ quả bắt buộc đối với thiết kế
Cam kết truy xuất nguồn gốc (Mục 3.2.d PHIEU V1.0) | Yêu cầu phi chức năng Traceability: 'Every settled slot traceable from stocking through harvest to the order line that sold it, and every order traceable back to its origin Batch'. Phiếu v1.4 viết lại: 'harvest is recorded per box, and each delivery order carries a QR code that traces it to the Batch and its boxes'. | Hệ thống phải liên kết được hộp (BoxId), nhật ký sự kiện của hộp, bản ghi thu hoạch theo hộp và đơn giao chứa cua của hộp đó.
Đặc tính sinh học lột xác (Scylla paramamosain) | Cua biển định kỳ lột xác để tăng trưởng. Quá trình lột xác loại bỏ hoàn toàn lớp vỏ ngoài của cá thể. | Tuyệt đối không sử dụng cơ thể con cua làm vật mang định danh trong suốt giai đoạn nuôi; vật mang định danh lúc nuôi bắt buộc phải là hạ tầng hộp nuôi cố định (BoxId).
Hiệu quả kinh tế thương mại (Mục 3.2.e PHIEU V1.0) | Nền tảng hướng tới sản phẩm cua thương phẩm có chi phí cạnh tranh, không đưa các giải pháp công nghệ làm đội giá thành một cách phi lý. | Chi phí giải pháp định danh không được vượt quá 1% giá trị con cua. Loại bỏ giải pháp thẻ điện tử RFID/NFC đắt đỏ; ưu tiên sử dụng mã hai chiều (QR Code). Phiếu v1.4 bỏ luôn tem in từng con: chỉ một mã QR cho mỗi đơn.
Tiêu chuẩn truy xuất quốc gia (Thông tư 17/2021/TT-BNNPTNT) | Quy định về truy xuất nguồn gốc thủy sản: thông tin truy xuất phải công khai cơ sở nuôi, thời gian thu hoạch, phương thức bảo quản. | Mã QR của đơn phải quét được bằng camera điện thoại thông minh phổ thông, dẫn tới trang truy xuất của đơn (trại, Lô, hồ sơ thu hoạch).
Mã QR theo đơn (BR-60, cần viết lại) | Phiếu v1.4: mỗi đơn giao có mã QR truy về Lô và các hộp. | Bắt buộc cho mọi đơn giao, không còn là tuỳ chọn theo Batch và không có phụ phí truy xuất (giá mỗi kg đã chốt trước); bỏ tem từng con và bỏ bao tiêu.
3. Các phương án đã cân nhắc
Phương án 1: Chỉ truy xuất theo Lô (một mã cho cả Lô)
Nội dung: Toàn bộ cá thể cua trong cùng một đợt nuôi chia sẻ chung một mã Batch duy nhất. Khi bán ra, khách hàng quét mã chỉ xem được thông tin tổng quan của Lô nuôi.
Ưu điểm: Triển khai đơn giản nhất; không phát sinh chi phí in tem riêng cho từng con cua và không tốn công quét mã lúc thu hoạch.
Nhược điểm: Không đáp ứng Phiếu v1.4 (mỗi đơn phải truy về Lô và các hộp); khách không xem được hồ sơ thu hoạch của chính phần cua mình nhận; không tạo được giá trị gia tăng khác biệt cho mô hình nuôi hộp RAS so với cua nuôi ao đầm truyền thống.
Phương án 2: Gắn thẻ vật lý cố định lên mai hoặc chân cua trong suốt chu kỳ nuôi
Nội dung: Bấm thẻ nhựa niêm phong hoặc dán tem trực tiếp lên mai hoặc chân cua ngay từ ngày đầu thả giống.
Ưu điểm: Về mặt trực giác, cá thể mang thẻ nhận diện liên tục từ ngày đầu đến ngày xuất bán.
Nhược điểm: Thất bại hoàn toàn về mặt sinh học: 100% thẻ gắn trên vỏ bị rụng sạch khi cua lột xác; gây tổn thương cơ học, stress sinh học và nhiễm khuẩn làm tăng vọt tỷ lệ cua chết.
Phương án 3: Ghi nhận thu hoạch theo hộp và một mã QR cho mỗi đơn giao — PHƯƠNG ÁN CHỌN (Phiếu v1.4)
Nội dung: Trong giai đoạn nuôi, số hộp (BoxId) là danh tính của con cua trong hộp, vì hệ RAS nuôi 1 con/1 hộp và cua không bò sang hộp khác. Khi thu hoạch, Operator ghi nhận theo hộp (HarvestRecord: hộp, thời điểm, khối lượng, hạng, ảnh chụp trực tiếp). Khi đóng một đơn giao, Operator chọn các hộp đã thu hoạch cho đơn; hệ thống sinh một mã QR duy nhất cho đơn (OrderQrCode), in trên phiếu giao hoặc nhãn thùng, trỏ tới trang truy xuất của đơn. Không in tem cho từng con.
Ưu điểm: Thích ứng hoàn toàn với đặc tính lột xác (cua lột bao nhiêu lần thì BoxId vẫn bất biến); không tốn vật tư tem và không tốn 5–10 giây quét mỗi con lúc thu hoạch; khách sỉ nhận hàng chỉ cần quét một mã cho cả đơn bằng camera điện thoại thông thường; đáp ứng đúng yêu cầu truy xuất của Phiếu v1.4.
Nhược điểm: Sau khi cua rời hộp và nằm chung trong một đơn, không phân biệt được con nào từ hộp nào (chỉ biết đơn gồm những hộp nào); độ chính xác phụ thuộc thao tác chọn đúng hộp khi đóng đơn.
Phương án 4: Gắn thẻ điện tử chống nước mặn RFID / NFC
Nội dung: Dùng vòng đeo chân hoặc cấy chip điện tử RFID/NFC chống nước biển cho từng con cua lúc thu hoạch.
Ưu điểm: Công nghệ hiện đại, quét không chạm hàng loạt (bulk scanning).
Nhược điểm: Chi phí quá đắt (5.000 – 15.000 đồng/thẻ + đầu đọc chuyên dụng 10 – 20 triệu đồng), ngốn tới 5–10% giá trị con cua; khách hàng cá nhân không có đầu đọc chuyên dụng; nước mặn ăn mòn điện hóa cao dễ gây hỏng mạch chip.
Ghi chú lịch sử: bản trước (từ Phiếu v1.2) chọn tem QR in buộc ở càng từng con lúc thu hoạch, theo kiểu chuyển giao định danh hai chặng hộp → tem. Phiếu v1.4 bỏ tem từng con: khách là người mua sỉ nhận cả đơn, tem từng con thêm vật tư và thao tác mà không thêm thông tin hữu ích cho đơn sỉ; truy xuất theo hộp đã đủ vì mỗi con một hộp.
4. So sánh theo bộ tiêu chí chung
Tiêu chí đánh giá | Trọng số | PA 1 (Theo Lô) | PA 2 (Gắn mai cua) | PA 3 (Theo hộp + QR theo đơn) | PA 4 (Chip RFID/NFC)
Tương thích đặc tính sinh học (Lột xác) | 30% | 5 | 1 | 5 | 4
Tính khả thi kinh tế (vật tư và công) | 25% | 5 | 3 | 5 | 1
Mức độ minh bạch chuỗi cung ứng (TP2) | 20% | 2 | 1 | 4 | 5
Tiện dụng cho người mua sỉ (Customer) | 15% | 3 | 2 | 5 | 2
Khả thi triển khai trong đồ án (TP2) | 10% | 5 | 2 | 5 | 2
Điểm tổng có trọng số | 100% | 4.10 | 1.75 | 4.80 | 2.95
Phân tích kết quả (chấm lại 04/11/2026 theo Phiếu v1.4): Phương án 2 nhận điểm liệt (1.75) do chống lại quy luật lột xác. Phương án 4 (2.95) bị loại vì đắt và khách sỉ không có đầu đọc chuyên dụng. Phương án 1 (4.10) rẻ nhưng không đáp ứng yêu cầu truy về các hộp của Phiếu v1.4. Phương án 3 đạt điểm cao nhất (4.80): danh tính theo hộp khi nuôi, ghi nhận thu hoạch theo hộp, và một mã QR cho cả đơn giao. Tem QR buộc càng từng con của bản trước (4.90 theo bộ tiêu chí cũ) bị bỏ vì tiêu chí tiện dụng nay đo theo khách sỉ nhận cả đơn và Phiếu v1.4 đã bỏ tem.
5. Phương án được chọn và lý do
QUYẾT ĐỊNH THIẾT KẾ (cập nhật 04/11/2026 theo Phiếu v1.4): Chọn Phương án 3. Giai đoạn nuôi dùng số hộp (BoxId) làm danh tính của con cua trong hộp. Khi thu hoạch, Operator ghi nhận theo hộp (HarvestRecord). Khi giao, mỗi đơn có một mã QR duy nhất (OrderQrCode, planned), tạo lúc Operator lập phiếu giao, tức lúc gán cua của các hộp vào đơn, truy về Lô và danh sách các hộp đã xuất cho đơn; khách quét mã để xem trại, Lô và hồ sơ thu hoạch. Bỏ tem QR buộc càng từng con (CrabItem_UUID) của bản trước. Phần này còn chờ Viên và Nhân xác nhận.
Những đánh đổi đã chấp nhận
Chấp nhận truy xuất tới mức hộp của đơn, không tới từng con trong đơn: khi một đơn gồm nhiều hộp, khách biết đơn gồm những hộp nào và hồ sơ thu hoạch của từng hộp, nhưng không phân biệt được con nào từ hộp nào sau khi cua đã rời hộp.
Chấp nhận phụ thuộc thao tác chọn đúng hộp khi đóng đơn: chọn sai hộp làm sai hồ sơ truy xuất. Rủi ro được giảm bằng cách chỉ cho chọn hộp đã có HarvestRecord, thuộc đúng Lô của đơn và chưa thuộc đơn khác, đồng thời ghi audit mọi lần sửa.
6. Cách làm (Thiết kế chi tiết luồng xử lý)
6.1 Cấu trúc mã QR của đơn
• Mã truy xuất của đơn: một chuỗi ngẫu nhiên duy nhất, không đoán được, gắn với đúng một đơn (đề xuất 12 ký tự cùng bảng chữ của mã tem hiện có); không ghép mã Lô hay số thứ tự đơn để tránh bị dò mã.
• Đường dẫn: trang truy xuất công khai /truy-xuat/{mã} trên địa chỉ cấu hình Trace:PublicBaseUrl (code hiện dùng đường này cho mã tem).
• In mã: một mã QR trên phiếu giao hoặc nhãn thùng của đơn; không cần decal chịu nước mặn vì không gắn gì lên con cua.
6.2 Ghi nhận thu hoạch theo hộp và đóng đơn
1. Operator mở đợt thu hoạch của Lô trong App (chế độ 'Thu hoạch Batch').
2. Chọn hộp Si theo số hộp (hoặc quét mã hộp) -> Hệ thống mở lịch sử SlotEvent của Si.
3. Operator lấy cua ra, cân và phân hạng; ghi HarvestRecord(SlotId = Si, thời điểm, khối lượng, hạng, ảnh chụp trực tiếp). Cua kém chất lượng (ốp, ngộp) được đánh dấu để bán qua đơn có hoá đơn (TL-23).
4. Slot Si chuyển trạng thái sang HARVESTED. Bản ghi thu hoạch chỉ ghi thêm, không sửa; sai thì thêm bản ghi đính chính.
5. Khi đóng một đơn giao (đơn đặt trước, đơn có hoá đơn hoặc đơn hàng cuối), Operator chọn các hộp đã thu hoạch cho đơn; hệ thống kiểm tra hộp thuộc đúng Lô của đơn và chưa thuộc đơn khác, rồi sinh OrderQrCode và gắn danh sách hộp vào đơn.
6.3 Trang truy xuất khi khách quét mã QR của đơn
Khi khách quét mã QR của đơn, trang web di động hiển thị các khối thông tin sau (Phiếu v1.4: trại, Lô và hồ sơ thu hoạch):
• Khối xuất xứ: tên trại, khu vực (không hiện địa chỉ riêng), mã Lô, ngày thả giống, cửa sổ thu hoạch.
• Khối hồ sơ thu hoạch: danh sách hộp của đơn, với ngày thu hoạch, khối lượng và hạng của từng hộp; các mốc lột xác nếu là cua lột. Không hiện ảnh, thức ăn, sức khoẻ chi tiết của hộp (các dữ liệu này chỉ dành cho nhà đầu tư của hàng hộp đó theo Phiếu v1.4) và không hiện chỉ số nước vì hệ thống không đo.
• Khối đơn: ngày giao và tổng kg cân lúc giao; với cua cấp đông bán qua đơn có hoá đơn InvoicedSale (lý do LowGrade) thì thêm ngày cấp đông và hạn dùng (theo trần bảo quản ở TL-23).
• Chứng nhận an toàn thực phẩm: Cam kết chất lượng tự công bố của cơ sở nuôi.
• Trang không hiện danh tính nhà đầu tư, giá bán, tiền cọc hay số tiền của đơn.
7. Đo lường (Bảng chỉ số nghiệp vụ)
Tên chỉ số | Công thức tính toán | Ngưỡng mong muốn | Ý nghĩa cảnh báo khi lệch
Tỷ lệ hộp thu hoạch có HarvestRecord | (Số hộp HARVESTED có HarvestRecord hợp lệ / Tổng hộp HARVESTED) x 100% | 100% | Dưới 100%: có hộp được giải phóng mà không ghi thu hoạch; hồ sơ truy xuất của đơn bị thiếu.
Tỷ lệ người mua quét mã truy xuất | (Số đơn được quét ít nhất một lần / Tổng đơn đã giao) x 100% | ≥ 30% | Phản ánh mức độ quan tâm của thị trường đối với tính minh bạch nguồn gốc.
Tỷ lệ lỗi mã QR không tồn tại | Số lượt quét QR báo lỗi 404 / Tổng lượt quét | = 0% | Nếu > 0%: Phát hiện mã QR giả mạo hoặc lỗi đồng bộ cơ sở dữ liệu.
Tỷ lệ đơn giao có mã QR và danh sách hộp | (Số đơn đã giao có OrderQrCode và ít nhất một hộp / Tổng đơn đã giao) x 100% | 100% | Dưới 100%: đơn được giao khi chưa đóng đủ hồ sơ; phải chặn ở bước giao.
8. Điều không được làm
Tuyệt đối không gắn thẻ vật lý trực tiếp lên thân/mai cua khi đang nuôi: Không làm trái quy luật sinh thái học lột xác và không gây tổn thương nhiễm khuẩn cho cá thể.
Không tái sử dụng mã QR của đơn: mỗi mã gắn với đúng một đơn, duy nhất vĩnh viễn, không cấp lại cho đơn khác.
Không giao đơn khi chưa có mã QR và danh sách hộp: yêu cầu này áp cho mọi đơn giao, không còn là tuỳ chọn theo Lô.
Không in tem cho từng con (bỏ theo Phiếu v1.4) và không hiện chi tiết hộp của nhà đầu tư (ảnh, thức ăn, sức khoẻ) trên trang truy xuất công khai.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
1. Phần truy xuất này còn chờ Viên (TP2: thu hoạch theo hộp, truy xuất) và Nhân (TP3: giao hàng, đơn) xác nhận: định dạng mã, nơi in mã (phiếu giao hay nhãn thùng) và các khối hiển thị.
Code hiện vẫn theo cách cũ: harvest_record (V016) bắt buộc crab_item_id và tag_id với tem ở trạng thái Printed; còn các bảng crab_tag, crab_item_event, tag_scan và trang /api/trace/{tagCode} theo mã tem; chưa có OrderQrCode. Ghi nhận thu hoạch theo hộp không cần tem và mã QR theo đơn là phần planned.
9.2 Danh sách việc cần làm tiếp
1. Thiết kế màn hình 'Thu hoạch theo hộp' trên ứng dụng Flutter: chọn hộp, cân, phân hạng và chụp ảnh liên tục cho cả đợt.
Xây dựng trang truy xuất nhẹ cho mã QR của đơn, tốc độ tải dưới 1 giây khi khách quét bằng điện thoại.
Đổi harvest_record để không bắt buộc crab_item và tem; thêm OrderQrCode gắn với sales_order và bảng nối đơn – hộp (planned); giữ các bảng tem trong ERD vật lý cho tới khi code đổi.
